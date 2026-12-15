using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Yumant
{
    public static class YumantCache
    {
        public class CacheEntry
        {
            public DateTime LastModified;
            public int WordCount;
            public string ProjectName;
        }

        public static Dictionary<string, CacheEntry> Files = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static bool isLoaded = false;
        private static bool isDirty = false;
        private static int revision = 0;
        private static readonly object syncRoot = new object();
        private static readonly SemaphoreSlim loadSemaphore = new SemaphoreSlim(1, 1);
        private static readonly SemaphoreSlim saveSemaphore = new SemaphoreSlim(1, 1);

        public static async Task LoadAsync()
        {
            if (isLoaded) return;
            await loadSemaphore.WaitAsync();
            if (isLoaded) { loadSemaphore.Release(); return; }

            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync("Yumant_Cache.dat");
                string content = await FileIO.ReadTextAsync(file);
                string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                foreach (string line in lines)
                {
                    string[] parts = line.Split('|');
                    if (parts.Length >= 4)
                    {
                        byte[] bytes = Convert.FromBase64String(parts[0]);
                        string path = Encoding.UTF8.GetString(bytes, 0, bytes.Length);

                        long ticks;
                        int words;

                        if (long.TryParse(parts[1], out ticks) && int.TryParse(parts[2], out words))
                        {
                            string projName = parts[3] == "null" ? null : parts[3];
                            lock (syncRoot) Files[path] = new CacheEntry { LastModified = new DateTime(ticks), WordCount = words, ProjectName = projName };
                        }
                    }
                }
            }
            catch { }
            finally
            {
                isLoaded = true;
                lock (syncRoot) isDirty = false;
                loadSemaphore.Release();
            }
        }

        public static async Task SaveAsync()
        {
            await saveSemaphore.WaitAsync();
            try
            {
                string snapshot;
                int savedRevision;
                lock (syncRoot)
                {
                    if (!isDirty) return;
                    StringBuilder sb = new StringBuilder(Files.Count * 64);
                    foreach (var kvp in Files)
                    {
                        string base64Path = Convert.ToBase64String(Encoding.UTF8.GetBytes(kvp.Key));
                        string projName = kvp.Value.ProjectName ?? "null";
                        sb.Append(base64Path).Append('|')
                            .Append(kvp.Value.LastModified.Ticks.ToString()).Append('|')
                            .Append(kvp.Value.WordCount.ToString()).Append('|')
                            .AppendLine(projName);
                    }
                    snapshot = sb.ToString();
                    savedRevision = revision;
                }

                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync("Yumant_Cache.dat", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, snapshot);
                lock (syncRoot)
                {
                    if (revision == savedRevision) isDirty = false;
                }
            }
            catch { }
            finally { saveSemaphore.Release(); }
        }

        public static bool TryGetEntry(string path, out CacheEntry entry)
        {
            lock (syncRoot) return Files.TryGetValue(path, out entry);
        }

        public static Dictionary<string, CacheEntry> GetSnapshot()
        {
            lock (syncRoot)
                return Files.ToDictionary(pair => pair.Key, pair => new CacheEntry
                {
                    LastModified = pair.Value.LastModified,
                    WordCount = pair.Value.WordCount,
                    ProjectName = pair.Value.ProjectName
                }, StringComparer.OrdinalIgnoreCase);
        }

        public static void Remove(string path)
        {
            if (String.IsNullOrEmpty(path)) return;
            lock (syncRoot)
            {
                if (Files.Remove(path)) { isDirty = true; revision++; }
            }
        }

        public static void RemovePathTree(string rootPath)
        {
            if (String.IsNullOrEmpty(rootPath)) return;
            string normalized = rootPath.TrimEnd('\\', '/');
            string backslashPrefix = normalized + "\\";
            string slashPrefix = normalized + "/";
            lock (syncRoot)
            {
                string[] keys = Files.Keys.Where(key =>
                    String.Equals(key, normalized, StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith(backslashPrefix, StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith(slashPrefix, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (keys.Length == 0) return;
                foreach (string key in keys) Files.Remove(key);
                isDirty = true;
                revision++;
            }
        }


        private static string DecodeUtf8(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return String.Empty;
            return Encoding.UTF8.GetString(bytes, 0, bytes.Length);
        }

        public static Task<Dictionary<string, long>> LoadFolderTicksAsync(StorageFolder root)
        {
            return LoadFolderTicksAsync(root, "Yumant_DiaryFolderTicks.dat");
        }

        public static async Task<Dictionary<string, long>> LoadFolderTicksAsync(StorageFolder root, string fileName)
        {
            if (root == null || String.IsNullOrEmpty(fileName)) return null;
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(fileName);
                string[] lines = (await FileIO.ReadTextAsync(file)).Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0 || !lines[0].StartsWith("ROOT|", StringComparison.Ordinal)) return null;
                string rootPath = DecodeUtf8(Convert.FromBase64String(lines[0].Substring(5)));
                if (!String.Equals(rootPath, root.Path, StringComparison.OrdinalIgnoreCase)) return null;
                Dictionary<string, long> result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split('|');
                    long ticks;
                    if (parts.Length != 2 || !Int64.TryParse(parts[1], out ticks)) continue;
                    string path = DecodeUtf8(Convert.FromBase64String(parts[0]));
                    result[path] = ticks;
                }
                return result;
            }
            catch { return null; }
        }

        public static Task SaveFolderTicksAsync(StorageFolder root, IDictionary<string, long> ticksByPath)
        {
            return SaveFolderTicksAsync(root, ticksByPath, "Yumant_DiaryFolderTicks.dat");
        }

        public static async Task SaveFolderTicksAsync(StorageFolder root, IDictionary<string, long> ticksByPath, string fileName)
        {
            if (root == null || ticksByPath == null || String.IsNullOrEmpty(fileName)) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|").AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(root.Path)));
                foreach (var pair in ticksByPath)
                    builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(pair.Key))).Append('|').AppendLine(pair.Value.ToString());
                StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(file, builder.ToString());
            }
            catch { }
        }

        private const string DiaryIndexFileName = "Yumant_DiaryIndex.dat";

        public static async Task<Dictionary<string, StorageFile>> LoadDiaryIndexAsync(StorageFolder root)
        {
            if (root == null) return null;
            try
            {
                StorageFile indexFile = await ApplicationData.Current.LocalFolder.GetFileAsync(DiaryIndexFileName);
                string content = await FileIO.ReadTextAsync(indexFile);
                string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0 || !lines[0].StartsWith("ROOT|")) return null;
                string savedRoot = DecodeUtf8(Convert.FromBase64String(lines[0].Substring(5)));
                if (!String.Equals(savedRoot, root.Path, StringComparison.OrdinalIgnoreCase)) return null;

                Dictionary<string, StorageFile> result = new Dictionary<string, StorageFile>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] parts = lines[i].Split('|');
                    if (parts.Length != 2) continue;
                    string relative = DecodeUtf8(Convert.FromBase64String(parts[1]));
                    string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (segments.Length == 0) continue;

                    StorageFolder current = root;
                    for (int j = 0; j < segments.Length - 1; j++)
                        current = await current.GetFolderAsync(segments[j]);
                    StorageFile file = await current.GetFileAsync(segments[segments.Length - 1]);
                    result[parts[0]] = file;
                }
                return result;
            }
            catch
            {
                return null;
            }
        }

        public static async Task SaveDiaryIndexAsync(StorageFolder root, IDictionary<string, StorageFile> files)
        {
            if (root == null || files == null) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|");
                builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(root.Path)));
                foreach (var pair in files)
                {
                    string path = pair.Value.Path;
                    if (path.Length <= root.Path.Length) continue;
                    string relative = path.Substring(root.Path.Length).TrimStart('\\', '/');
                    builder.Append(pair.Key);
                    builder.Append('|');
                    builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                }
                StorageFile indexFile = await ApplicationData.Current.LocalFolder.CreateFileAsync(DiaryIndexFileName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(indexFile, builder.ToString());
            }
            catch { }
        }

        public static async Task InvalidateDiaryIndexAsync()
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(DiaryIndexFileName);
                await file.DeleteAsync();
            }
            catch { }
        }


        private const string DiaryAllFilesFileName = "Yumant_DiaryAllFiles.dat";
        private const string DiaryFoldersFileName = "Yumant_DiaryFolders.dat";

        public static async Task<Dictionary<string, StorageFile>> LoadDiaryAllFilesAsync(StorageFolder root)
        {
            if (root == null) return null;
            try
            {
                StorageFile index = await ApplicationData.Current.LocalFolder.GetFileAsync(DiaryAllFilesFileName);
                string content = await FileIO.ReadTextAsync(index);
                string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0 || !lines[0].StartsWith("ROOT|")) return null;
                string savedRoot = DecodeUtf8(Convert.FromBase64String(lines[0].Substring(5)));
                if (!String.Equals(savedRoot, root.Path, StringComparison.OrdinalIgnoreCase)) return null;

                Dictionary<string, StorageFile> result = new Dictionary<string, StorageFile>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    try
                    {
                        string relative = DecodeUtf8(Convert.FromBase64String(lines[i]));
                        string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                        if (segments.Length == 0) continue;
                        StorageFolder current = root;
                        for (int j = 0; j < segments.Length - 1; j++) current = await current.GetFolderAsync(segments[j]);
                        StorageFile file = await current.GetFileAsync(segments[segments.Length - 1]);
                        result[file.Path] = file;
                    }
                    catch { }
                }
                return result;
            }
            catch { return null; }
        }

        public static async Task SaveDiaryAllFilesAsync(StorageFolder root, IDictionary<string, StorageFile> files)
        {
            if (root == null || files == null) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|");
                builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(root.Path)));
                foreach (StorageFile file in files.Values)
                {
                    if (file == null || file.Path.Length <= root.Path.Length) continue;
                    string relative = file.Path.Substring(root.Path.Length).TrimStart('\\', '/');
                    builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                }
                StorageFile index = await ApplicationData.Current.LocalFolder.CreateFileAsync(DiaryAllFilesFileName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(index, builder.ToString());
            }
            catch { }
        }

        public static async Task<List<StorageFolder>> LoadDiaryFoldersAsync(StorageFolder root)
        {
            if (root == null) return null;
            try
            {
                StorageFile index = await ApplicationData.Current.LocalFolder.GetFileAsync(DiaryFoldersFileName);
                string content = await FileIO.ReadTextAsync(index);
                string[] lines = content.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0 || !lines[0].StartsWith("ROOT|")) return null;
                string savedRoot = DecodeUtf8(Convert.FromBase64String(lines[0].Substring(5)));
                if (!String.Equals(savedRoot, root.Path, StringComparison.OrdinalIgnoreCase)) return null;

                List<StorageFolder> result = new List<StorageFolder>();
                result.Add(root);
                for (int i = 1; i < lines.Length; i++)
                {
                    try
                    {
                        string relative = DecodeUtf8(Convert.FromBase64String(lines[i]));
                        if (String.IsNullOrEmpty(relative)) continue;
                        string[] segments = relative.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                        StorageFolder current = root;
                        foreach (string segment in segments) current = await current.GetFolderAsync(segment);
                        if (!result.Any(f => String.Equals(f.Path, current.Path, StringComparison.OrdinalIgnoreCase))) result.Add(current);
                    }
                    catch { }
                }
                return result;
            }
            catch { return null; }
        }

        public static async Task SaveDiaryFoldersAsync(StorageFolder root, IEnumerable<StorageFolder> folders)
        {
            if (root == null || folders == null) return;
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("ROOT|");
                builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(root.Path)));
                foreach (StorageFolder folder in folders)
                {
                    if (folder == null || String.Equals(folder.Path, root.Path, StringComparison.OrdinalIgnoreCase) || folder.Path.Length <= root.Path.Length) continue;
                    string relative = folder.Path.Substring(root.Path.Length).TrimStart('\\', '/');
                    builder.AppendLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(relative)));
                }
                StorageFile index = await ApplicationData.Current.LocalFolder.CreateFileAsync(DiaryFoldersFileName, CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(index, builder.ToString());
            }
            catch { }
        }

        public static async Task InvalidateDiaryCachesAsync()
        {
            string[] names = new string[] { DiaryIndexFileName, DiaryAllFilesFileName, DiaryFoldersFileName };
            foreach (string name in names)
            {
                try
                {
                    StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(name);
                    await file.DeleteAsync();
                }
                catch { }
            }
        }



        private static readonly string[] StorageIndexFileNames = new string[]
        {
            "Yumant_Cache.dat",
            "Yumant_DiaryIndex.dat",
            "Yumant_DiaryAllFiles.dat",
            "Yumant_DiaryFolders.dat",
            "Yumant_DiaryFolderTicks.dat",
            "Yumant_ProjectFoldersIndex.dat",
            "Yumant_ProjectFilesIndex.dat",
            "Yumant_ProjectFolderTicks.dat",
            "Yumant_NotesFoldersIndex.dat",
            "Yumant_NotesFolderTicks.dat",
            "Yumant_DiaryGraphCache.dat",
            "Yumant_DiaryGraphLayout.dat"
        };

        private static async Task DeleteLocalFilesAsync(IEnumerable<string> names)
        {
            if (names == null) return;
            foreach (string name in names)
            {
                if (String.IsNullOrEmpty(name)) continue;
                try
                {
                    StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(name);
                    await file.DeleteAsync();
                }
                catch { }
            }
        }

        private static void ClearMemoryCache()
        {
            lock (syncRoot)
            {
                Files.Clear();
                isLoaded = false;
                isDirty = false;
                revision++;
            }
        }

        // A storage-root change invalidates every path-based index. Source documents
        // are never touched; only app-local cache and index files are removed.
        public static async Task ResetForStorageChangeAsync(bool resetWritingHistory = false)
        {
            await saveSemaphore.WaitAsync();
            try
            {
                await loadSemaphore.WaitAsync();
                try
                {
                    ClearMemoryCache();
                    List<string> files = new List<string>(StorageIndexFileNames);
                    if (resetWritingHistory)
                    {
                        files.Add("Yumant_WordStatistics.log");
                        files.Add("Yumant_WordStatisticsBaseline.dat");
                    }
                    await DeleteLocalFilesAsync(files);
                }
                finally { loadSemaphore.Release(); }
            }
            finally { saveSemaphore.Release(); }
        }

        public static async Task InvalidateProjectIndexesAsync()
        {
            await DeleteLocalFilesAsync(new string[]
            {
                "Yumant_ProjectFoldersIndex.dat",
                "Yumant_ProjectFilesIndex.dat",
                "Yumant_ProjectFolderTicks.dat"
            });
        }

        // Full program reset: keep diary/project/note documents and user backups,
        // but remove local indexes, graph caches and the word-statistics journal.
        public static async Task ResetProgramDataAsync()
        {
            await saveSemaphore.WaitAsync();
            try
            {
                await loadSemaphore.WaitAsync();
                try
                {
                    ClearMemoryCache();
                    List<string> files = new List<string>(StorageIndexFileNames);
                    files.Add("Yumant_WordStatistics.log");
                    files.Add("Yumant_WordStatisticsBaseline.dat");
                    await DeleteLocalFilesAsync(files);
                }
                finally { loadSemaphore.Release(); }
            }
            finally { saveSemaphore.Release(); }
        }

        public static void Update(string path, DateTime lastModified, int wordCount, string projectName)
        {
            if (String.IsNullOrEmpty(path)) return;
            lock (syncRoot)
            {
                CacheEntry existing;
                if (Files.TryGetValue(path, out existing) &&
                    existing.LastModified == lastModified &&
                    existing.WordCount == wordCount &&
                    String.Equals(existing.ProjectName ?? String.Empty, projectName ?? String.Empty, StringComparison.Ordinal))
                    return;
                Files[path] = new CacheEntry { LastModified = lastModified, WordCount = wordCount, ProjectName = projectName };
                isDirty = true;
                revision++;
            }
        }
    }
}