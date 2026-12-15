using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;

namespace Yumant
{
    public sealed partial class HomePage : Page
    {
        private sealed class SummaryTopicCount
        {
            public string Title;
            public int Count;
            public StorageFile File;
        }

        private sealed class SummaryPeriodOption
        {
            public string Key;
            public string Label;
            public DateTime Start;
            public DateTime End;
        }

        private bool isSummaryRefreshing;
        private bool isSummaryRefreshPending;
        private bool isSummaryPeriodListUpdating;
        private string summaryCachePeriod = String.Empty;
        private Dictionary<string, SummaryTopicCount> summaryIndexCache = new Dictionary<string, SummaryTopicCount>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, SummaryTopicCount> summaryProfilesCache = new Dictionary<string, SummaryTopicCount>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, SummaryTopicCount> summaryPlacesCache = new Dictionary<string, SummaryTopicCount>(StringComparer.OrdinalIgnoreCase);

        private void InvalidateYearlySummaryCache()
        {
            summaryCachePeriod = String.Empty;
        }

        // Список периодов, который сейчас лежит в SummaryPeriodValueComboBox.
        // Пересобираем ComboBox только если список действительно изменился.
        private string summaryPeriodListSignature = String.Empty;

        // Даём ComboBox полностью завершить собственный выбор (закрыть выпадающий
        // список) до того, как мы начнём менять его содержимое. Изменение Items
        // внутри обработчика SelectionChanged того же ComboBox приводит к
        // аварийному завершению приложения на уровне WinRT, которое нельзя
        // перехватить через try/catch.
        private async Task YieldToDispatcherAsync()
        {
            bool failed = false;
            try
            {
                await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => { });
            }
            catch
            {
                failed = true;
            }
            if (failed) await Task.Yield();
        }

        private async void SummaryPeriodComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isSummaryPeriodListUpdating || !IsHomePageSelected("Summary")) return;
            try
            {
                ComboBoxItem modeItem = SummaryPeriodComboBox == null ? null : SummaryPeriodComboBox.SelectedItem as ComboBoxItem;
                if (modeItem != null && modeItem.Tag != null)
                    SaveSetting("SummaryPeriodMode", modeItem.Tag.ToString());
                summaryCachePeriod = String.Empty;
                await YieldToDispatcherAsync();
                if (!IsHomePageSelected("Summary")) return;
                await RefreshYearlySummaryAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[YUMANT SUMMARY] Ошибка выбора режима: " + ex);
            }
        }

        private async void SummaryPeriodValueComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isSummaryPeriodListUpdating || !IsHomePageSelected("Summary")) return;
            try
            {
                ComboBoxItem valueItem = SummaryPeriodValueComboBox == null ? null : SummaryPeriodValueComboBox.SelectedItem as ComboBoxItem;
                if (valueItem != null && valueItem.Tag != null)
                    SaveSetting("SummaryPeriodValue", valueItem.Tag.ToString());
                await YieldToDispatcherAsync();
                if (!IsHomePageSelected("Summary")) return;
                await RefreshYearlySummaryAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[YUMANT SUMMARY] Ошибка выбора периода: " + ex);
            }
        }

        private async Task RefreshYearlySummaryAsync()
        {
            string summaryStage = "проверка элементов раздела";
            if (SummaryPeriodComboBox == null || SummaryPeriodValueComboBox == null ||
                SummaryIndexItemsPanel == null || SummaryProfilesItemsPanel == null || SummaryPlacesItemsPanel == null)
                return;

            // Если пользователь быстро переключает несколько периодов подряд,
            // не теряем последнее изменение и не запускаем два пересчёта одновременно.
            if (isSummaryRefreshing)
            {
                isSummaryRefreshPending = true;
                return;
            }

            isSummaryRefreshing = true;
            try
            {
                summaryStage = "получение списка файлов дневника";
                List<StorageFile> dailyFiles = GetSummaryDailyFiles();
                summaryStage = "чтение выбранного режима периода";
                string selectedMode = ReadStringSetting("SummaryPeriodMode", "YEAR");
                if (selectedMode != "ALL" && selectedMode != "YEAR" && selectedMode != "MONTH" && selectedMode != "SEASON")
                    selectedMode = "YEAR";

                isSummaryPeriodListUpdating = true;
                int modeIndex = selectedMode == "YEAR" ? 0 : selectedMode == "MONTH" ? 1 : selectedMode == "SEASON" ? 2 : 3;
                if (SummaryPeriodComboBox.SelectedIndex != modeIndex)
                    SummaryPeriodComboBox.SelectedIndex = modeIndex;
                isSummaryPeriodListUpdating = false;

                summaryStage = "построение списка доступных периодов";
                List<SummaryPeriodOption> options = BuildSummaryPeriodOptions(selectedMode, dailyFiles);
                if (selectedMode != "ALL" && options.Count == 0)
                    options.Add(CreateCurrentSummaryPeriodOption(selectedMode));

                isSummaryPeriodListUpdating = true;
                summaryStage = "обновление выпадающего списка периодов";

                // Не пересобираем выпадающий список, если набор периодов не изменился:
                // повторное Clear()/Add() при каждом выборе — главная причина вылета.
                string newSignature = selectedMode + "|" + String.Join("|",
                    options.Select(o => o.Key + "=" + YumantLocalization.T(o.Label)).ToArray());
                if (!String.Equals(newSignature, summaryPeriodListSignature, StringComparison.Ordinal) ||
                    SummaryPeriodValueComboBox.Items.Count != options.Count)
                {
                    SummaryPeriodValueComboBox.Items.Clear();
                    foreach (SummaryPeriodOption option in options)
                    {
                        SummaryPeriodValueComboBox.Items.Add(new ComboBoxItem
                        {
                            Content = YumantLocalization.T(option.Label),
                            Tag = option.Key
                        });
                    }
                    summaryPeriodListSignature = newSignature;
                }

                SummaryPeriodValueComboBox.Visibility = selectedMode == "ALL" ? Visibility.Collapsed : Visibility.Visible;
                SummaryPeriodValueComboBox.IsEnabled = options.Count > 0;

                SummaryPeriodOption selectedOption = null;
                if (selectedMode != "ALL" && options.Count > 0)
                {
                    string savedValue = ReadStringSetting("SummaryPeriodValue", String.Empty);
                    selectedOption = options.FirstOrDefault(x => String.Equals(x.Key, savedValue, StringComparison.Ordinal));
                    if (selectedOption == null)
                    {
                        DateTime today = DateTime.Today;
                        DateTime currentPeriodStart = selectedMode == "YEAR"
                            ? new DateTime(today.Year, 1, 1)
                            : selectedMode == "MONTH"
                                ? new DateTime(today.Year, today.Month, 1)
                                : GetSummarySeasonStart(today);
                        selectedOption = options.FirstOrDefault(x => x.Start == currentPeriodStart);
                    }
                    if (selectedOption == null) selectedOption = options[0];

                    int selectedIndex = options.IndexOf(selectedOption);
                    if (SummaryPeriodValueComboBox.SelectedIndex != selectedIndex)
                        SummaryPeriodValueComboBox.SelectedIndex = selectedIndex;
                    SaveSetting("SummaryPeriodValue", selectedOption.Key);
                }
                else
                {
                    SummaryPeriodValueComboBox.SelectedIndex = -1;
                }
                isSummaryPeriodListUpdating = false;

                DateTime? periodStart = selectedOption == null ? (DateTime?)null : selectedOption.Start;
                DateTime? periodEnd = selectedOption == null ? (DateTime?)null : selectedOption.End;
                string selectedPeriodKey = selectedOption == null ? String.Empty : selectedOption.Key;
                string cacheKey = selectedMode == "ALL" ? "ALL" : selectedMode + "|" + selectedPeriodKey;
                string periodLabel = selectedMode == "ALL" || selectedOption == null
                    ? YumantLocalization.T("За всё время")
                    : selectedOption.Label;

                if (!String.Equals(summaryCachePeriod, cacheKey, StringComparison.Ordinal))
                {
                    summaryStage = "подсчёт ссылок в записях дневника";
                    if (SummaryStatusText != null)
                        SummaryStatusText.Text = YumantLocalization.T("Подсчёт упоминаний…");
                    await BuildSummaryCountsAsync(periodStart, periodEnd, dailyFiles);
                    summaryCachePeriod = cacheKey;
                }

                summaryStage = "подготовка палитр и списков упоминаний";
                Color[] indexPalette = GetSummaryPalette(0);
                Color[] profilesPalette = GetSummaryPalette(1);
                Color[] placesPalette = GetSummaryPalette(2);

                PopulateSummaryCategory(SummaryIndexItemsPanel, summaryIndexCache, YumantLocalization.T("Пока нет упоминаний"), indexPalette);
                PopulateSummaryCategory(SummaryProfilesItemsPanel, summaryProfilesCache, YumantLocalization.T("Пока нет упоминаний"), profilesPalette);
                PopulateSummaryCategory(SummaryPlacesItemsPanel, summaryPlacesCache, YumantLocalization.T("Пока нет упоминаний"), placesPalette);

                summaryStage = "построение круговых диаграмм";
                UpdateSummaryPieChart(SummaryIndexPieChartCanvas, summaryIndexCache, indexPalette, SummaryIndexChartTotalText);
                UpdateSummaryPieChart(SummaryProfilesPieChartCanvas, summaryProfilesCache, profilesPalette, SummaryProfilesChartTotalText);
                UpdateSummaryPieChart(SummaryPlacesPieChartCanvas, summaryPlacesCache, placesPalette, SummaryPlacesChartTotalText);

                if (SummaryStatusText != null)
                {
                    int total = summaryIndexCache.Values.Sum(x => x.Count) +
                                summaryProfilesCache.Values.Sum(x => x.Count) +
                                summaryPlacesCache.Values.Sum(x => x.Count);
                    SummaryStatusText.Text = total.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) +
                        " " + YumantLocalization.T("упоминаний за ") + YumantLocalization.T(periodLabel);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[YUMANT SUMMARY] Ошибка на этапе: " + summaryStage);
                System.Diagnostics.Debug.WriteLine(ex.ToString());
                if (SummaryStatusText != null)
                    SummaryStatusText.Text = YumantLocalization.T("Не удалось построить итоги: ") + ex.Message;
            }
            finally
            {
                isSummaryPeriodListUpdating = false;
                isSummaryRefreshing = false;
            }

            // Запускаем один дополнительный проход по последнему выбранному
            // периоду, если выбор изменился, пока предыдущий подсчёт ожидал файлы.
            if (isSummaryRefreshPending)
            {
                isSummaryRefreshPending = false;
                await RefreshYearlySummaryAsync();
            }
        }

        private List<SummaryPeriodOption> BuildSummaryPeriodOptions(string mode, List<StorageFile> dailyFiles)
        {
            List<DateTime> dates = new List<DateTime>();
            foreach (StorageFile file in dailyFiles)
            {
                DateTime date;
                if (TryGetSummaryDiaryDate(file, out date)) dates.Add(date.Date);
            }

            List<SummaryPeriodOption> result = new List<SummaryPeriodOption>();
            if (mode == "ALL") return result;

            if (mode == "YEAR")
            {
                foreach (int year in dates.Select(x => x.Year).Distinct().OrderByDescending(x => x))
                {
                    DateTime start = new DateTime(year, 1, 1);
                    result.Add(new SummaryPeriodOption { Key = year.ToString(), Label = year.ToString(), Start = start, End = start.AddYears(1) });
                }
            }
            else if (mode == "MONTH")
            {
                foreach (DateTime start in dates.Select(x => new DateTime(x.Year, x.Month, 1)).Distinct().OrderByDescending(x => x))
                {
                    result.Add(new SummaryPeriodOption
                    {
                        Key = start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                        Label = start.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture),
                        Start = start,
                        End = start.AddMonths(1)
                    });
                }
            }
            else if (mode == "SEASON")
            {
                foreach (DateTime start in dates.Select(GetSummarySeasonStart).Distinct().OrderByDescending(x => x))
                {
                    result.Add(new SummaryPeriodOption
                    {
                        Key = start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                        Label = GetSummarySeasonLabel(start),
                        Start = start,
                        End = start.AddMonths(3)
                    });
                }
            }

            return result;
        }

        private SummaryPeriodOption CreateCurrentSummaryPeriodOption(string mode)
        {
            DateTime today = DateTime.Today;
            if (mode == "YEAR")
            {
                DateTime start = new DateTime(today.Year, 1, 1);
                return new SummaryPeriodOption { Key = today.Year.ToString(), Label = today.Year.ToString(), Start = start, End = start.AddYears(1) };
            }
            if (mode == "MONTH")
            {
                DateTime start = new DateTime(today.Year, today.Month, 1);
                return new SummaryPeriodOption
                {
                    Key = start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                    Label = start.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture),
                    Start = start,
                    End = start.AddMonths(1)
                };
            }
            DateTime seasonStart = GetSummarySeasonStart(today);
            return new SummaryPeriodOption
            {
                Key = seasonStart.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                Label = GetSummarySeasonLabel(seasonStart),
                Start = seasonStart,
                End = seasonStart.AddMonths(3)
            };
        }

        private DateTime GetSummarySeasonStart(DateTime date)
        {
            if (date.Month == 12) return new DateTime(date.Year, 12, 1);
            if (date.Month <= 2) return new DateTime(Math.Max(1, date.Year - 1), 12, 1);
            if (date.Month <= 5) return new DateTime(date.Year, 3, 1);
            if (date.Month <= 8) return new DateTime(date.Year, 6, 1);
            return new DateTime(date.Year, 9, 1);
        }

        private string GetSummarySeasonLabel(DateTime start)
        {
            string season = start.Month == 12 ? "Зима" : start.Month == 3 ? "Весна" : start.Month == 6 ? "Лето" : "Осень";
            string years = start.Month == 12
                ? start.Year.ToString() + "/" + (start.Year + 1).ToString()
                : start.Year.ToString();
            return YumantLocalization.T(season) + " " + years;
        }

        private List<StorageFile> GetSummaryDailyFiles()
        {
            Dictionary<string, StorageFile> unique = new Dictionary<string, StorageFile>(StringComparer.OrdinalIgnoreCase);

            // The diary scanner can replace entries while a period refresh is
            // running. Work from defensive snapshots and ignore stale StorageFile
            // handles rather than allowing a WinRT property access to terminate
            // the page's async selection handler.
            List<StorageFile> candidates = new List<StorageFile>();
            try { candidates.AddRange(diaryFiles.Values.ToList()); }
            catch { }
            try { candidates.AddRange(allDiaryFiles.Values.ToList()); }
            catch { }

            foreach (StorageFile file in candidates)
            {
                DateTime date;
                if (file == null || !TryGetSummaryDiaryDate(file, out date))
                    continue;

                try
                {
                    string path = file.Path;
                    if (!String.IsNullOrEmpty(path) && !unique.ContainsKey(path))
                        unique.Add(path, file);
                }
                catch
                {
                    // A stale or revoked file token is not a valid diary entry.
                }
            }

            return unique.Values.OrderBy(f => SafeSummaryFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
        }

        private string SafeSummaryFileName(StorageFile file)
        {
            try { return file == null ? String.Empty : file.Name; }
            catch { return String.Empty; }
        }

        private bool TryGetSummaryDiaryDate(StorageFile file, out DateTime date)
        {
            date = DateTime.MinValue;
            try
            {
                if (file == null || IsFolderDiaryNote(file, "Index") ||
                    IsFolderDiaryNote(file, "Profiles") || IsFolderDiaryNote(file, "Places"))
                    return false;

                string name = System.IO.Path.GetFileNameWithoutExtension(file.Name);
                return DateTime.TryParseExact(name, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out date);
            }
            catch
            {
                // StorageFile metadata may become unavailable if access to a
                // connected diary folder was revoked or the file was moved.
                return false;
            }
        }

        private async Task BuildSummaryCountsAsync(DateTime? periodStart, DateTime? periodEnd, List<StorageFile> dailyFiles)
        {
            summaryIndexCache = new Dictionary<string, SummaryTopicCount>(StringComparer.OrdinalIgnoreCase);
            summaryProfilesCache = new Dictionary<string, SummaryTopicCount>(StringComparer.OrdinalIgnoreCase);
            summaryPlacesCache = new Dictionary<string, SummaryTopicCount>(StringComparer.OrdinalIgnoreCase);

            Dictionary<string, string> categoryByTitle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, StorageFile> fileByTitle = new Dictionary<string, StorageFile>(StringComparer.OrdinalIgnoreCase);

            StorageFolder referencesRoot = null;
            try { referencesRoot = await EnsureDiaryFilesFolderAsync(); }
            catch { }
            string[] folderNames = new string[] { "INDEX", "PROFILES", "PLACES" };
            string[] oldFolderNames = new string[] { "Index", "Profiles", "Places" };
            string[] categoryNames = new string[] { "Index", "Profiles", "Places" };
            for (int i = 0; i < folderNames.Length; i++)
            {
                List<StorageFile> referenceFiles = new List<StorageFile>();
                try
                {
                    if (referencesRoot != null)
                    {
                        StorageFolder folder = await referencesRoot.GetFolderAsync(folderNames[i]);
                        referenceFiles = await GetSupportedFilesRecursiveAsync(folder);
                    }
                }
                catch { }
                // Старые папки остаются доступными для совместимости и миграционного периода.
                if (referenceFiles.Count == 0 && diaryFolder != null)
                {
                    try
                    {
                        StorageFolder oldFolder = await diaryFolder.GetFolderAsync(oldFolderNames[i]);
                        referenceFiles = await GetSupportedFilesRecursiveAsync(oldFolder);
                    }
                    catch { }
                }
                foreach (StorageFile referenceFile in referenceFiles)
                {
                    if (referenceFile == null) continue;
                    try
                    {
                        string title = System.IO.Path.GetFileNameWithoutExtension(referenceFile.Name).Trim();
                        if (String.IsNullOrWhiteSpace(title)) continue;
                        if (!categoryByTitle.ContainsKey(title))
                        {
                            categoryByTitle[title] = categoryNames[i];
                            fileByTitle[title] = referenceFile;
                        }
                    }
                    catch
                    {
                        // Skip inaccessible reference entries without aborting the summary.
                    }
                }
            }

            Regex linkExpression = new Regex(@"\[\[([^\[\]\r\n]+?)\]\]");
            List<StorageFile> selectedFiles = new List<StorageFile>();
            foreach (StorageFile file in dailyFiles)
            {
                if (file == null) continue;
                if (!periodStart.HasValue || !periodEnd.HasValue)
                {
                    selectedFiles.Add(file);
                    continue;
                }

                DateTime date;
                if (TryGetSummaryDiaryDate(file, out date) &&
                    date.Date >= periodStart.Value && date.Date < periodEnd.Value)
                    selectedFiles.Add(file);
            }

            foreach (StorageFile diaryFile in selectedFiles)
            {
                string content = String.Empty;
                try { content = await FileIO.ReadTextAsync(diaryFile); }
                catch { continue; }
                MatchCollection matches = linkExpression.Matches(content);
                foreach (Match match in matches)
                {
                    string target = match.Groups[1].Value.Trim();
                    int aliasIndex = target.IndexOf('|');
                    if (aliasIndex >= 0) target = target.Substring(0, aliasIndex).Trim();
                    int headingIndex = target.IndexOf('#');
                    if (headingIndex >= 0) target = target.Substring(0, headingIndex).Trim();
                    target = target.Replace('/', '\\');
                    target = System.IO.Path.GetFileNameWithoutExtension(target).Trim();
                    string category;
                    if (String.IsNullOrWhiteSpace(target) || !categoryByTitle.TryGetValue(target, out category)) continue;

                    Dictionary<string, SummaryTopicCount> destination =
                        category == "Index" ? summaryIndexCache :
                        (category == "Profiles" ? summaryProfilesCache : summaryPlacesCache);
                    SummaryTopicCount entry;
                    if (!destination.TryGetValue(target, out entry))
                    {
                        StorageFile targetFile;
                        fileByTitle.TryGetValue(target, out targetFile);
                        entry = new SummaryTopicCount { Title = target, Count = 0, File = targetFile };
                        destination[target] = entry;
                    }
                    entry.Count++;
                }
            }
        }

        private Color[] GetSummaryPalette(int categoryIndex)
        {
            // Единая контрастная палитра для всех трёх диаграмм.
            // Каждый сегмент получает самостоятельный цвет, а не оттенок одного базового цвета.
            // Порядок цветов одинаков во всех категориях: одинаковый номер позиции
            // в списке соответствует одинаковому цвету на соседних диаграммах.
            return new Color[]
            {
                Color.FromArgb(255, 230, 159, 0),    // оранжевый
                Color.FromArgb(255, 86, 180, 233),   // голубой
                Color.FromArgb(255, 0, 158, 115),    // бирюзово-зелёный
                Color.FromArgb(255, 213, 94, 0),     // vermilion
                Color.FromArgb(255, 204, 121, 167),  // розово-лиловый
                Color.FromArgb(255, 0, 114, 178),    // синий
                Color.FromArgb(255, 240, 228, 66),   // жёлтый
                Color.FromArgb(255, 117, 112, 179),  // фиолетовый
                Color.FromArgb(255, 102, 166, 30),   // зелёный
                Color.FromArgb(255, 166, 86, 40)     // коричнево-оранжевый
            };
        }

        private Color GetSummaryItemColor(Color[] palette, int index)
        {
            if (palette != null && index >= 0 && index < palette.Length)
                return palette[index];

            // Для длинных списков генерируем дополнительные различимые цвета,
            // чтобы после первых десяти элементов не повторять один и тот же набор.
            double hue = ((index * 137.50776405003785) % 360.0 + 360.0) % 360.0;
            double saturation = 0.72;
            double value = 0.95;
            double chroma = value * saturation;
            double section = hue / 60.0;
            double x = chroma * (1.0 - Math.Abs((section % 2.0) - 1.0));
            double red = 0.0;
            double green = 0.0;
            double blue = 0.0;

            if (section < 1.0) { red = chroma; green = x; }
            else if (section < 2.0) { red = x; green = chroma; }
            else if (section < 3.0) { green = chroma; blue = x; }
            else if (section < 4.0) { green = x; blue = chroma; }
            else if (section < 5.0) { red = x; blue = chroma; }
            else { red = chroma; blue = x; }

            double offset = value - chroma;
            return Color.FromArgb(255,
                (byte)Math.Round((red + offset) * 255.0),
                (byte)Math.Round((green + offset) * 255.0),
                (byte)Math.Round((blue + offset) * 255.0));
        }

        private void UpdateSummaryPieChart(
            Canvas canvas,
            Dictionary<string, SummaryTopicCount> values,
            Color[] palette,
            TextBlock totalText)
        {
            if (canvas == null) return;

            canvas.Children.Clear();
            List<SummaryTopicCount> ordered = values.Values
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            int total = ordered.Sum(x => x.Count);
            if (totalText != null)
                totalText.Text = total.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " " + YumantLocalization.T("упоминаний");

            double canvasSize = 150.0;
            double center = canvasSize / 2.0;
            double radius = 72.0;

            if (total <= 0 || ordered.Count == 0)
            {
                Ellipse empty = new Ellipse
                {
                    Width = radius * 2,
                    Height = radius * 2,
                    Fill = new SolidColorBrush(Color.FromArgb(255, 77, 77, 77))
                };
                Canvas.SetLeft(empty, center - radius);
                Canvas.SetTop(empty, center - radius);
                canvas.Children.Add(empty);
                return;
            }

            if (ordered.Count == 1)
            {
                Ellipse full = new Ellipse
                {
                    Width = radius * 2,
                    Height = radius * 2,
                    Fill = new SolidColorBrush(GetSummaryItemColor(palette, 0))
                };
                Canvas.SetLeft(full, center - radius);
                Canvas.SetTop(full, center - radius);
                canvas.Children.Add(full);
                return;
            }

            double startAngle = -90.0;
            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].Count <= 0) continue;
                double sweepAngle = 360.0 * ordered[i].Count / total;
                double endAngle = startAngle + sweepAngle;

                // Слишком узкий сектор не рисуем (дуга почти нулевой длины), а сектор
                // почти в 360° рисуем кругом: ArcSegment с совпадающими точками
                // начала и конца не определён.
                if (sweepAngle < 0.05)
                {
                    startAngle = endAngle;
                    continue;
                }
                if (sweepAngle > 359.95)
                {
                    Ellipse whole = new Ellipse
                    {
                        Width = radius * 2,
                        Height = radius * 2,
                        Fill = new SolidColorBrush(GetSummaryItemColor(palette, i))
                    };
                    Canvas.SetLeft(whole, center - radius);
                    Canvas.SetTop(whole, center - radius);
                    canvas.Children.Add(whole);
                    startAngle = endAngle;
                    continue;
                }
                double startRadians = startAngle * Math.PI / 180.0;
                double endRadians = endAngle * Math.PI / 180.0;
                Windows.Foundation.Point startPoint = new Windows.Foundation.Point(
                    center + radius * Math.Cos(startRadians),
                    center + radius * Math.Sin(startRadians));
                Windows.Foundation.Point endPoint = new Windows.Foundation.Point(
                    center + radius * Math.Cos(endRadians),
                    center + radius * Math.Sin(endRadians));

                PathFigure figure = new PathFigure
                {
                    StartPoint = new Windows.Foundation.Point(center, center),
                    IsClosed = true
                };
                figure.Segments.Add(new LineSegment { Point = startPoint });
                figure.Segments.Add(new ArcSegment
                {
                    Point = endPoint,
                    Size = new Windows.Foundation.Size(radius, radius),
                    SweepDirection = SweepDirection.Clockwise,
                    IsLargeArc = sweepAngle > 180.0
                });
                PathGeometry geometry = new PathGeometry();
                geometry.Figures.Add(figure);
                Path slice = new Path
                {
                    Data = geometry,
                    Fill = new SolidColorBrush(GetSummaryItemColor(palette, i)),
                    Stroke = new SolidColorBrush(Color.FromArgb(255, 45, 45, 45)),
                    StrokeThickness = 1
                };
                canvas.Children.Add(slice);
                startAngle = endAngle;
            }
        }

        private void PopulateSummaryCategory(
            StackPanel panel,
            Dictionary<string, SummaryTopicCount> values,
            string emptyText,
            Color[] palette)
        {
            if (panel == null) return;
            panel.Children.Clear();
            List<SummaryTopicCount> ordered = values.Values
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            int total = ordered.Sum(x => x.Count);
            if (ordered.Count == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = emptyText,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(GetSummarySecondaryTextColor()),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                SummaryTopicCount entry = ordered[i];
                Grid row = new Grid
                {
                    Margin = new Thickness(0, 0, 0, 9),
                    Tag = entry.File,
                    IsTapEnabled = entry.File != null
                };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Tapped += SummaryTopic_Tapped;

                Border colorMark = new Border
                {
                    Width = 8,
                    Height = 8,
                    Background = new SolidColorBrush(GetSummaryItemColor(palette, i)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(colorMark, 0);
                row.Children.Add(colorMark);

                TextBlock rank = new TextBlock
                {
                    Text = (i + 1).ToString("00"),
                    FontSize = 12,
                    Foreground = new SolidColorBrush(GetSummarySecondaryTextColor()),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(rank, 1);
                row.Children.Add(rank);

                TextBlock title = new TextBlock
                {
                    Text = entry.Title,
                    FontSize = 14,
                    Foreground = new SolidColorBrush(GetHomeThemeForeground()),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(title, 2);
                row.Children.Add(title);

                double percent = total <= 0 ? 0 : (double)entry.Count * 100.0 / total;
                TextBlock count = new TextBlock
                {
                    Text = entry.Count.ToString("N0") + " · " + percent.ToString("0.#") + "%",
                    FontSize = 12,
                    Foreground = GetAccentBrush(),
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(count, 3);
                row.Children.Add(count);

                panel.Children.Add(row);
            }

        }

        private Color GetSummarySecondaryTextColor()
        {
            return IsLightHomeTheme()
                ? Color.FromArgb(255, 105, 105, 105)
                : Color.FromArgb(255, 150, 156, 165);
        }

        private async void SummaryTopic_Tapped(object sender, TappedRoutedEventArgs e)
        {
            try
            {
                FrameworkElement element = sender as FrameworkElement;
                StorageFile file = element == null ? null : element.Tag as StorageFile;
                if (file != null) await OpenEditorAsync(file);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[YUMANT SUMMARY] Ошибка открытия заметки: " + ex);
            }
        }
    }
}
