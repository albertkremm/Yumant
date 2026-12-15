
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Yumant
{
    // Фоновое и постоянное сканирование папки дневника.
    //
    // Схема работы:
    //  1. Тяжёлая часть (обход папок, чтение изменённых файлов, подсчёт слов)
    //     выполняется в потоке пула через Task.Run и интерфейс не блокирует.
    //  2. Фоновый поток не трогает ни элементы управления, ни словари приложения:
    //     он получает снимок кэша и возвращает готовый результат.
    //  3. Результат объединяется с данными приложения в UI-потоке, одним
    //     блоком без await внутри, поэтому гонок за diaryFiles / YumantCache нет.
    //  4. Инкрементальная сверка выполняется при запуске, возвращении в главное
    //     окно и по команде пользователя. Неизменённые файлы повторно не читаются.

    public sealed partial class HomePage
    {
        private sealed class ScannedDiaryFile
        {
            public string FilePath;
            public DateTime LastModified;
            public int WordCount;
        }

        private sealed class DiaryScanResult
        {
            // Дата (yyyy-MM-dd) -> файл записи
            public Dictionary<string, StorageFile> Files =
                new Dictionary<string, StorageFile>();

            // Все поддерживаемые заметки дневника, не только файлы с датой в имени.
            public Dictionary<string, StorageFile> AllFiles =
                new Dictionary<string, StorageFile>(StringComparer.OrdinalIgnoreCase);

            public Dictionary<string, StorageFolder> Folders =
                new Dictionary<string, StorageFolder>(StringComparer.OrdinalIgnoreCase);

            public Dictionary<string, long> FolderModifiedTicks =
                new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            // Файлы, которые новые или изменились с момента снимка кэша
            public List<ScannedDiaryFile> Updated =
                new List<ScannedDiaryFile>();

            // Снимок кэша (путь -> дата изменения), с которым сравнивали файлы
            public Dictionary<string, DateTime> KnownDates;
        }

        private sealed class ScanProgressInfo
        {
            public int Done;
            public int Total;
        }

        private void StartInitialBackgroundSync()
        {
            if (initialSyncStarted) return;
            initialSyncStarted = true;
            isSyncing = true;
            ShowScanProgressStart();
            InitialSyncWorkerAsync();
        }

        private void StartReturnHomeIncrementalSync()
        {
            if (!initialSyncStarted || isSyncing || returnHomeSyncRunning) return;
            returnHomeSyncRunning = true;
            isSyncing = true;
            ReturnHomeIncrementalSyncWorkerAsync();
        }

        private async void ReturnHomeIncrementalSyncWorkerAsync()
        {
            try
            {
                // Повторный вход в главное окно выполняет только инкрементальную сверку.
                // Индексы и даты папок уже сохранены, содержимое неизменённых файлов не читается.
                await SyncDiskInBackgroundAsync(false);
            }
            catch { }
            finally
            {
                returnHomeSyncRunning = false;
                isSyncing = false;
                if (LoadingProgressBar != null && LoadingProgressBar.Value < 100)
                    HideScanProgressText();
            }
        }

        private async void InitialSyncWorkerAsync()
        {
            try
            {
                await SyncDiskInBackgroundAsync();

                // После первичной сверки обновляем граф, чтобы в нём появились новые файлы.
                if (IsHomePageSelected("Graph"))
                {
                    try
                    {
                        await RefreshNotesGraphAsync();
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            finally
            {
                isSyncing = false;

                if (LoadingProgressBar != null &&
                    LoadingProgressBar.Value < 100)
                {
                    HideScanProgressText();
                }
            }
        }

        // showProgress — показывать общий процент сканирования библиотеки.
        // projectTotalHint — общее число файлов проектов для расчёта процента.
        // refreshUi — после слияния обновить плитки, календарь и статистику.
        // Возвращает true, если данные дневника изменились.
        private async Task<bool> RunDiaryScanPassAsync(
            bool showProgress,
            int projectTotalHint,
            bool refreshUi)
        {
            // Если проход уже идёт, дожидаемся его окончания.
            while (isDiaryScanRunning)
                await Task.Delay(100);

            StorageFolder root = diaryFolder;

            if (root == null)
                return false;

            isDiaryScanRunning = true;

            DiaryScanResult result = null;

            try
            {
                // Снимок кэша берём здесь, в UI-потоке.
                Dictionary<string, DateTime> knownDates =
                    new Dictionary<string, DateTime>(
                        StringComparer.OrdinalIgnoreCase);

                Dictionary<string, YumantCache.CacheEntry> cacheSnapshot = YumantCache.GetSnapshot();
                foreach (var pair in cacheSnapshot)
                    knownDates[pair.Key] = pair.Value.LastModified;

                List<StorageFolder> knownFolders = diaryScanFolders.Values.ToList();
                Dictionary<string, long> knownFolderTicks = new Dictionary<string, long>(diaryFolderModifiedTicks, StringComparer.OrdinalIgnoreCase);
                bool fullScan = forceFullDiaryScan || !diaryFolderIndexLoaded;

                // Progress<T> создан в UI-потоке, поэтому вызывает обработчик тоже в нём.
                Progress<ScanProgressInfo> progress = null;

                if (showProgress)
                {
                    progress = new Progress<ScanProgressInfo>(
                        delegate(ScanProgressInfo info)
                        {
                            UpdateScanProgress(
                                info.Done,
                                info.Total,
                                0,
                                projectTotalHint);
                        });
                }

                result = await Task.Run(
                    () => ScanDiaryFolderAsync(
                        root,
                        knownDates,
                        knownFolders,
                        knownFolderTicks,
                        fullScan,
                        progress));
            }
            catch
            {
                result = null;
            }
            finally
            {
                isDiaryScanRunning = false;
            }

            if (result == null)
                return false;

            return await MergeDiaryScanResultAsync(
                root,
                result,
                refreshUi);
        }

        // Выполняется в потоке пула. Интерфейс и поля страницы не трогает.
        private async Task<DiaryScanResult> ScanDiaryFolderAsync(
            StorageFolder root,
            Dictionary<string, DateTime> knownDates,
            List<StorageFolder> knownFolders,
            Dictionary<string, long> knownFolderTicks,
            bool fullScan,
            IProgress<ScanProgressInfo> progress)
        {
            DiaryScanResult result = new DiaryScanResult();
            result.KnownDates = knownDates;

            List<StorageFile> files = new List<StorageFile>();

            // Полный обход выполняется только при первом подключении папки или
            // когда постоянный индекс отсутствует. В обычном режиме идём по
            // сохранённым папкам и открываем только найденные в них файлы.
            if (fullScan)
            {
                files = await GetSupportedFilesRecursiveAsync(root);
                await CollectDiaryFoldersRecursiveAsync(root, result.Folders);
                foreach (StorageFolder folder in result.Folders.Values)
                {
                    try
                    {
                        Windows.Storage.FileProperties.BasicProperties folderProperties = await folder.GetBasicPropertiesAsync();
                        result.FolderModifiedTicks[folder.Path] = folderProperties.DateModified.DateTime.Ticks;
                    }
                    catch { }
                }
            }
            else
            {
                Queue<StorageFolder> queue = new Queue<StorageFolder>();
                HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (knownFolders != null)
                {
                    foreach (StorageFolder knownFolder in knownFolders)
                        if (knownFolder != null && visited.Add(knownFolder.Path)) queue.Enqueue(knownFolder);
                }
                if (visited.Count == 0) { visited.Add(root.Path); queue.Enqueue(root); }

                while (queue.Count > 0)
                {
                    StorageFolder current = queue.Dequeue();
                    result.Folders[current.Path] = current;
                    bool folderChanged = true;
                    try
                    {
                        Windows.Storage.FileProperties.BasicProperties folderProperties = await current.GetBasicPropertiesAsync();
                        long currentTicks = folderProperties.DateModified.DateTime.Ticks;
                        long knownTicks;
                        folderChanged = !knownFolderTicks.TryGetValue(current.Path, out knownTicks) || knownTicks != currentTicks;
                        result.FolderModifiedTicks[current.Path] = currentTicks;
                    }
                    catch { }

                    // Прямые файлы проверяем по DateModified каждый запуск, но список
                    // вложенных каталогов перечитываем только при изменении самой папки.
                    try
                    {
                        IReadOnlyList<StorageFile> directFiles = await current.GetFilesAsync();
                        foreach (StorageFile file in directFiles)
                        {
                            string extension = file.FileType.ToLowerInvariant();
                            if (extension == ".md" || extension == ".txt" || extension == ".markdown")
                                files.Add(file);
                        }
                    }
                    catch { }

                    if (folderChanged)
                    {
                        try
                        {
                            IReadOnlyList<StorageFolder> children = await current.GetFoldersAsync();
                            foreach (StorageFolder child in children)
                            {
                                if (visited.Add(child.Path)) queue.Enqueue(child);
                            }
                        }
                        catch { }
                    }
                }
            }

            foreach (StorageFile file in files)
            {
                if (file == null) continue;
                result.AllFiles[file.Path] = file;
                DateTime date;
                if (TryGetDiaryDate(file, out date))
                    result.Files[date.ToString("yyyy-MM-dd")] = file;
            }

            List<StorageFile> diaryList = result.AllFiles.Values.ToList();
            int total = diaryList.Count;
            int[] done = new int[] { 0 };
            SemaphoreSlim throttle = libraryScanThrottle;

            // Ограничиваем и число одновременно выполняющихся операций, и размер
            // списка Task: при большом дневнике Surface RT не создаёт тысячи задач сразу.
            const int scanBatchSize = 32;
            for (int offset = 0; offset < diaryList.Count; offset += scanBatchSize)
            {
                List<Task<ScannedDiaryFile>> scanTasks = new List<Task<ScannedDiaryFile>>();
                int limit = Math.Min(diaryList.Count, offset + scanBatchSize);
                for (int i = offset; i < limit; i++)
                {
                    StorageFile file = diaryList[i];
                    if (file != null)
                        scanTasks.Add(ScanDiaryFileAsync(file, knownDates, throttle, progress, done, total));
                }

                ScannedDiaryFile[] scannedFiles = await Task.WhenAll(scanTasks);
                foreach (ScannedDiaryFile scanned in scannedFiles)
                    if (scanned != null) result.Updated.Add(scanned);
            }

            return result;
        }

        private async Task<ScannedDiaryFile> ScanDiaryFileAsync(
            StorageFile file,
            Dictionary<string, DateTime> knownDates,
            SemaphoreSlim throttle,
            IProgress<ScanProgressInfo> progress,
            int[] done,
            int total)
        {
            await throttle.WaitAsync();
            try
            {
                try
                {
                    var props = await file.GetBasicPropertiesAsync();
                    DateTime modified = props.DateModified.DateTime;
                    DateTime known;
                    if (!knownDates.TryGetValue(file.Path, out known) || known != modified)
                    {
                        string text = await FileIO.ReadTextAsync(file);
                        return new ScannedDiaryFile
                        {
                            FilePath = file.Path,
                            LastModified = modified,
                            WordCount = CountWords(text)
                        };
                    }
                }
                catch { }
                return null;
            }
            finally
            {
                int completed = Interlocked.Increment(ref done[0]);
                if (progress != null && (completed % 10 == 0 || completed == total))
                    progress.Report(new ScanProgressInfo { Done = completed, Total = total });
                throttle.Release();
            }
        }

        private async Task CollectDiaryFoldersRecursiveAsync(
            StorageFolder folder,
            Dictionary<string, StorageFolder> result)
        {
            if (folder == null) return;
            Queue<StorageFolder> queue = new Queue<StorageFolder>();
            queue.Enqueue(folder);
            while (queue.Count > 0)
            {
                StorageFolder current = queue.Dequeue();
                if (current == null || result.ContainsKey(current.Path)) continue;
                result[current.Path] = current;
                try
                {
                    IReadOnlyList<StorageFolder> children = await current.GetFoldersAsync();
                    foreach (StorageFolder child in children)
                        if (child != null && !result.ContainsKey(child.Path)) queue.Enqueue(child);
                }
                catch { }
            }
        }

        private async Task<bool> MergeDiaryScanResultAsync(
            StorageFolder root,
            DiaryScanResult result,
            bool refreshUi)
        {
            // Папку дневника могли сменить, пока шёл проход, — результат устарел.
            if (diaryFolder == null ||
                !String.Equals(
                    diaryFolder.Path,
                    root.Path,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Дальше и до сохранения кэша await нет — слияние атомарно для UI-потока.
            bool indexWasLoaded = diaryFolderIndexLoaded;
            bool listChanged =
                !DiaryFileMapsEqual(diaryFiles, result.Files);
            bool allFilesChanged = !DiaryAllFileMapsEqual(allDiaryFiles, result.AllFiles);
            bool foldersChanged = !DiaryFolderMapsEqual(diaryScanFolders, result.Folders);
            bool folderTicksChanged = diaryFolderModifiedTicks.Count != result.FolderModifiedTicks.Count ||
                diaryFolderModifiedTicks.Any(pair => !result.FolderModifiedTicks.ContainsKey(pair.Key) || result.FolderModifiedTicks[pair.Key] != pair.Value);

            bool wordsChanged = false;

            if (listChanged)
            {
                diaryFiles.Clear();
                foreach (var pair in result.Files) diaryFiles[pair.Key] = pair.Value;
            }

            if (allFilesChanged)
            {
                allDiaryFiles.Clear();
                foreach (var pair in result.AllFiles) allDiaryFiles[pair.Key] = pair.Value;
            }

            if (foldersChanged)
            {
                diaryScanFolders.Clear();
                foreach (var pair in result.Folders) diaryScanFolders[pair.Key] = pair.Value;
            }
            diaryFolderModifiedTicks.Clear();
            foreach (var pair in result.FolderModifiedTicks) diaryFolderModifiedTicks[pair.Key] = pair.Value;
            diaryFolderIndexLoaded = true;

            foreach (ScannedDiaryFile scanned in result.Updated)
            {
                DateTime knownBefore;

                bool hadBefore =
                    result.KnownDates.TryGetValue(
                        scanned.FilePath,
                        out knownBefore);

                YumantCache.CacheEntry existing;

                bool existsNow = YumantCache.TryGetEntry(scanned.FilePath, out existing);

                // Если запись кэша изменилась, пока шёл проход (например, её обновил
                // редактор при сохранении), более свежие данные не перезаписываем.
                if (existsNow &&
                    (!hadBefore || existing.LastModified != knownBefore))
                {
                    continue;
                }

                YumantCache.Update(
                    scanned.FilePath,
                    scanned.LastModified,
                    scanned.WordCount,
                    null);

                wordsChanged = true;
            }

            // Удалённые записи убираем из статистического кэша, чтобы старые пути
            // не продолжали влиять на общий счётчик слов и граф.
            string diaryRootPath = root.Path.TrimEnd('\\', '/');
            HashSet<string> liveDiaryPaths = new HashSet<string>(result.AllFiles.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (var cachedPair in YumantCache.GetSnapshot())
            {
                string cachedPath = cachedPair.Key;
                if ((cachedPath.StartsWith(diaryRootPath + "\\", StringComparison.OrdinalIgnoreCase) ||
                     cachedPath.StartsWith(diaryRootPath + "/", StringComparison.OrdinalIgnoreCase)) &&
                    !liveDiaryPaths.Contains(cachedPath))
                {
                    YumantCache.Remove(cachedPath);
                    wordsChanged = true;
                }
            }

            if (!listChanged && !allFilesChanged && !foldersChanged && !folderTicksChanged && !wordsChanged && indexWasLoaded)
                return false;

            RebuildDiaryWordCounts();

            if (wordsChanged)
                await YumantCache.SaveAsync();

            if (listChanged || !indexWasLoaded)
                await YumantCache.SaveDiaryIndexAsync(root, diaryFiles);
            if (allFilesChanged || !indexWasLoaded)
                await YumantCache.SaveDiaryAllFilesAsync(root, allDiaryFiles);
            if (foldersChanged || !indexWasLoaded)
                await YumantCache.SaveDiaryFoldersAsync(root, diaryScanFolders.Values);
            if (folderTicksChanged || !indexWasLoaded)
                await YumantCache.SaveFolderTicksAsync(root, diaryFolderModifiedTicks);

            // После успешного полного прохода больше не запускаем полное сканирование
            // при следующих открытиях/синхронизациях.
            forceFullDiaryScan = false;

            if (refreshUi)
            {
                await RefreshHomeAsync();

                if (IsHomePageSelected("Statistics"))
                {
                    await RefreshStatisticsAsync();
                }
                else if (IsHomePageSelected("Graph"))
                {
                    await RefreshNotesGraphAsync();
                }
            }

            return true;
        }

        private static bool DiaryAllFileMapsEqual(
            Dictionary<string, StorageFile> first,
            Dictionary<string, StorageFile> second)
        {
            if (first.Count != second.Count) return false;
            foreach (var pair in first)
                if (!second.ContainsKey(pair.Key)) return false;
            return true;
        }

        private static bool DiaryFolderMapsEqual(
            Dictionary<string, StorageFolder> first,
            Dictionary<string, StorageFolder> second)
        {
            if (first.Count != second.Count) return false;
            foreach (var pair in first)
                if (!second.ContainsKey(pair.Key)) return false;
            return true;
        }

        private static bool DiaryFileMapsEqual(
            Dictionary<string, StorageFile> first,
            Dictionary<string, StorageFile> second)
        {
            if (first.Count != second.Count)
                return false;

            foreach (var pair in first)
            {
                StorageFile other;

                if (!second.TryGetValue(pair.Key, out other))
                    return false;

                if (!String.Equals(
                    pair.Value.Path,
                    other.Path,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        // Количество слов по датам для календаря (точки под числами).
        private void RebuildDiaryWordCounts()
        {
            diaryWordCounts.Clear();

            foreach (var pair in diaryFiles.ToList())
            {
                if (YumantCache.Files.ContainsKey(pair.Value.Path))
                {
                    diaryWordCounts[pair.Key] =
                        YumantCache.Files[pair.Value.Path].WordCount;
                }
            }
        }
    }
}
