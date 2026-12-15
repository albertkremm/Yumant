using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.AccessCache;

namespace Yumant
{
    public sealed partial class MainPage
    {
        private const string ProjectsFolderTokenKey = "Yumant_ProjectsFolder";
        private const string ProjectsRootToken = "Yumant_ProjectsRoot";

        private bool statisticsFolderCacheLoaded;
        private string statisticsDiaryRootPath;
        private string statisticsProjectsRootPath;

        private void InvalidateStatisticsFolderCache()
        {
            statisticsFolderCacheLoaded = false;
            statisticsDiaryRootPath = null;
            statisticsProjectsRootPath = null;
        }

        private async Task LoadStatisticsFolderCacheAsync()
        {
            statisticsFolderCacheLoaded = true;
            statisticsDiaryRootPath = null;
            statisticsProjectsRootPath = null;

            try
            {
                string diaryToken = ReadStringSetting(DiaryFolderTokenKey, "");
                if (!String.IsNullOrEmpty(diaryToken))
                {
                    StorageFolder folder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(diaryToken);
                    statisticsDiaryRootPath = folder.Path;
                }
            }
            catch { }

            if (String.IsNullOrEmpty(statisticsDiaryRootPath))
            {
                try
                {
                    StorageFolder folder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(DiaryFolderToken);
                    statisticsDiaryRootPath = folder.Path;
                }
                catch { }
            }

            try
            {
                string projectsToken = ReadStringSetting(ProjectsFolderTokenKey, "");
                if (!String.IsNullOrEmpty(projectsToken))
                {
                    StorageFolder folder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(projectsToken);
                    statisticsProjectsRootPath = folder.Path;
                }
            }
            catch { }

            if (String.IsNullOrEmpty(statisticsProjectsRootPath))
            {
                try
                {
                    StorageFolder folder = await StorageApplicationPermissions.FutureAccessList.GetFolderAsync(ProjectsRootToken);
                    statisticsProjectsRootPath = folder.Path;
                }
                catch { }
            }
        }

        private bool IsPathInsideFolder(string filePath, string folderPath)
        {
            if (String.IsNullOrEmpty(filePath) || String.IsNullOrEmpty(folderPath)) return false;
            string root = folderPath.TrimEnd('\\', '/');
            if (root.Length == 0) return false;
            if (filePath.Length <= root.Length) return false;
            if (!filePath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
            char separator = filePath[root.Length];
            return separator == '\\' || separator == '/';
        }

        private async Task<string> GetStatisticsSourceAsync(StorageFile file)
        {
            if (file == null) return null;
            if (String.IsNullOrEmpty(file.Path)) return null;
            if (String.Equals(file.Name, AutoSaveDraftName, StringComparison.OrdinalIgnoreCase)) return null;

            if (!statisticsFolderCacheLoaded)
                await LoadStatisticsFolderCacheAsync();

            if (IsPathInsideFolder(file.Path, statisticsDiaryRootPath)) return "Diary";
            if (IsPathInsideFolder(file.Path, statisticsProjectsRootPath)) return "Projects";

            return null;
        }

        private async Task InitializeStatisticsBaselineAsync(StorageFile file, string text)
        {
            if (file == null) return;
            try
            {
                string source = await GetStatisticsSourceAsync(file);
                if (source == null) return;

                int count = await Task.Run(() => WordStatisticsJournal.CountWords(text));
                await WordStatisticsJournal.InitializeBaselineAsync(file, source, count);
            }
            catch { }
        }

        private async Task RecordStatisticsAfterSaveAsync(StorageFile file, int count)
        {
            if (file == null) return;
            try
            {
                string source = await GetStatisticsSourceAsync(file);
                if (source == null) return;

                DateTime recordDate = DateTime.Now;

                if (source == "Diary")
                {
                    string name = System.IO.Path.GetFileNameWithoutExtension(file.Name);
                    DateTime parsedDate;

                    if (DateTime.TryParseExact(name, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out parsedDate))
                    {
                        recordDate = parsedDate;
                    }
                    else
                    {
                        recordDate = file.DateCreated.DateTime;
                    }
                }

                string projName = null;
                if (source == "Projects")
                {
                    string path = file.Path;
                    string root = statisticsProjectsRootPath;
                    if (!String.IsNullOrEmpty(root) && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        string rel = path.Substring(root.Length).TrimStart('\\', '/');
                        int slash = rel.IndexOfAny(new char[] { '\\', '/' });
                        if (slash > 0) projName = rel.Substring(0, slash);
                    }
                }

                await WordStatisticsJournal.RecordSavedWithDateAsync(
                    file, source, count, recordDate, file.Path, projName);

                // Общий кэш меняется сразу при сохранении; домашняя страница подхватит
                // обновлённое количество слов без полного обхода папки проектов.
                try
                {
                    var props = await file.GetBasicPropertiesAsync();
                    YumantCache.Update(file.Path, props.DateModified.DateTime, count, projName);
                    await YumantCache.SaveAsync();
                }
                catch { }
            }
            catch { }
        }
    }
}