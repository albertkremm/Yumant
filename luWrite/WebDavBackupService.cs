using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Web.Http;

namespace Yumant
{
    internal sealed class WebDavProgressInfo
    {
        public string Stage { get; private set; }
        public string Detail { get; private set; }
        public int Percent { get; private set; }
        public int CompletedFiles { get; private set; }
        public int TotalFiles { get; private set; }

        public WebDavProgressInfo(string stage, string detail, int percent, int completedFiles, int totalFiles)
        {
            Stage = stage ?? String.Empty;
            Detail = detail ?? String.Empty;
            Percent = Math.Max(0, Math.Min(100, percent));
            CompletedFiles = Math.Max(0, completedFiles);
            TotalFiles = Math.Max(0, totalFiles);
        }
    }

    // WebDAV file-level backup. The service never deletes remote or local data;
    // restore merges files into the selected local roots.
    internal sealed class WebDavBackupService : IDisposable
    {
        private readonly HttpClient client = new HttpClient();
        private readonly Uri serverRoot;
        private readonly string authorization;
        private readonly IProgress<WebDavProgressInfo> progress;

        private sealed class ProgressCounter
        {
            public int Completed;
            public int Total;
        }

        public WebDavBackupService(string serverUrl, string user, string password, IProgress<WebDavProgressInfo> progressReporter)
        {
            string normalized = (serverUrl ?? "").Trim().TrimEnd('/') + "/";
            serverRoot = new Uri(normalized, UriKind.Absolute);
            authorization = "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes((user ?? "") + ":" + (password ?? "")));
            progress = progressReporter;
        }

        public async Task<string> CreateBackupAsync(string remoteFolder, IDictionary<string, StorageFolder> roots)
        {
            Report("Подсчёт локальных файлов", "Подготовка списка файлов", 0, 0, 0);

            int totalFiles = 0;
            foreach (KeyValuePair<string, StorageFolder> root in roots)
            {
                if (root.Value != null)
                    totalFiles += await CountLocalFilesAsync(root.Value);
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string backupPath = CombinePath(remoteFolder, "backup_" + stamp);
            Uri backupUri = Resolve(backupPath);

            Report("Создание папки резервной копии", "Подключение к WebDAV и подготовка папки", 2, 0, totalFiles);
            await EnsureCollectionAsync(backupUri);

            ProgressCounter counter = new ProgressCounter();
            counter.Total = totalFiles;

            foreach (KeyValuePair<string, StorageFolder> root in roots)
            {
                if (root.Value == null) continue;
                Uri categoryUri = Resolve(CombinePath(backupPath, root.Key));
                Report("Подготовка раздела", root.Key, GetTransferPercent(counter), counter.Completed, counter.Total);
                await EnsureCollectionAsync(categoryUri);
                await UploadFolderAsync(root.Value, categoryUri, root.Key, counter);
            }

            Report("Резервная копия завершена", totalFiles == 0 ? "Нет файлов для передачи" : "Передано файлов: " + counter.Completed.ToString() + " из " + counter.Total.ToString(), 100, counter.Completed, counter.Total);
            return backupPath;
        }

        public async Task RestoreBackupAsync(string backupPath, IDictionary<string, StorageFolder> roots)
        {
            Report("Проверка резервной копии на сервере", "Получение списка файлов WebDAV", 0, 0, 0);

            int totalFiles = 0;
            foreach (KeyValuePair<string, StorageFolder> root in roots)
            {
                if (root.Value == null) continue;
                Uri categoryUri = Resolve(CombinePath(backupPath, root.Key));
                totalFiles += await CountRemoteFilesAsync(categoryUri, root.Key);
            }

            ProgressCounter counter = new ProgressCounter();
            counter.Total = totalFiles;
            Report("Подготовка восстановления", "Найдено файлов: " + totalFiles.ToString(), 3, 0, totalFiles);

            foreach (KeyValuePair<string, StorageFolder> root in roots)
            {
                if (root.Value == null) continue;
                Uri categoryUri = Resolve(CombinePath(backupPath, root.Key));
                await DownloadFolderAsync(categoryUri, root.Value, root.Key, counter);
            }

            Report("Восстановление завершено", totalFiles == 0 ? "Нет файлов для восстановления" : "Все файлы обработаны", 100, counter.Completed, counter.Total);
        }

        private async Task<int> CountLocalFilesAsync(StorageFolder local)
        {
            int count = 0;
            IReadOnlyList<StorageFile> files = await local.GetFilesAsync();
            count += files.Count;
            IReadOnlyList<StorageFolder> folders = await local.GetFoldersAsync();
            foreach (StorageFolder folder in folders)
                count += await CountLocalFilesAsync(folder);
            return count;
        }

        private async Task UploadFolderAsync(StorageFolder local, Uri remote, string relativePath, ProgressCounter counter)
        {
            IReadOnlyList<StorageFolder> folders = await local.GetFoldersAsync();
            foreach (StorageFolder folder in folders)
            {
                string childPath = CombinePath(relativePath, folder.Name);
                Uri child = new Uri(remote.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(folder.Name) + "/");
                Report("Создание папки", childPath, GetTransferPercent(counter), counter.Completed, counter.Total);
                await EnsureCollectionAsync(child);
                await UploadFolderAsync(folder, child, childPath, counter);
            }

            IReadOnlyList<StorageFile> files = await local.GetFilesAsync();
            foreach (StorageFile file in files)
            {
                string filePath = CombinePath(relativePath, file.Name);
                Report("Передача файлов на WebDAV", filePath, GetTransferPercent(counter), counter.Completed, counter.Total);
                Uri target = new Uri(remote.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(file.Name));
                using (HttpRequestMessage request = CreateRequest(new HttpMethod("PUT"), target))
                using (IRandomAccessStreamWithContentType stream = await file.OpenReadAsync())
                {
                    request.Content = new HttpStreamContent(stream);
                    using (HttpResponseMessage response = await client.SendRequestAsync(request))
                    {
                        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Created && response.StatusCode != HttpStatusCode.NoContent)
                            throw new Exception("WebDAV PUT: " + response.StatusCode.ToString() + " — " + file.Name);
                    }
                }
                counter.Completed++;
                Report("Передача файлов на WebDAV", filePath, GetTransferPercent(counter), counter.Completed, counter.Total);
            }
        }

        private async Task<int> CountRemoteFilesAsync(Uri remote, string relativePath)
        {
            Report("Проверка резервной копии на сервере", relativePath, 0, 0, 0);
            string xml = await PropFindAsync(remote);
            XDocument document = XDocument.Parse(xml);
            XNamespace dav = "DAV:";
            int count = 0;

            foreach (XElement response in document.Descendants(dav + "response"))
            {
                XElement hrefElement = response.Element(dav + "href");
                if (hrefElement == null) continue;
                Uri itemUri;
                if (!Uri.TryCreate(serverRoot, hrefElement.Value, out itemUri)) continue;
                if (String.Equals(itemUri.AbsoluteUri.TrimEnd('/'), remote.AbsoluteUri.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) continue;

                XElement resourceType = response.Descendants(dav + "resourcetype").FirstOrDefault();
                bool isCollection = resourceType != null && resourceType.Element(dav + "collection") != null;
                string name = Uri.UnescapeDataString(itemUri.Segments.Last().TrimEnd('/'));
                if (String.IsNullOrEmpty(name)) continue;

                if (isCollection)
                    count += await CountRemoteFilesAsync(itemUri, CombinePath(relativePath, name));
                else
                    count++;
            }
            return count;
        }

        private async Task DownloadFolderAsync(Uri remote, StorageFolder local, string relativePath, ProgressCounter counter)
        {
            string xml = await PropFindAsync(remote);
            XDocument document = XDocument.Parse(xml);
            XNamespace dav = "DAV:";

            foreach (XElement response in document.Descendants(dav + "response"))
            {
                XElement hrefElement = response.Element(dav + "href");
                if (hrefElement == null) continue;
                Uri itemUri;
                if (!Uri.TryCreate(serverRoot, hrefElement.Value, out itemUri)) continue;
                if (String.Equals(itemUri.AbsoluteUri.TrimEnd('/'), remote.AbsoluteUri.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) continue;

                XElement resourceType = response.Descendants(dav + "resourcetype").FirstOrDefault();
                bool isCollection = resourceType != null && resourceType.Element(dav + "collection") != null;
                string name = Uri.UnescapeDataString(itemUri.Segments.Last().TrimEnd('/'));
                if (String.IsNullOrEmpty(name)) continue;
                string itemPath = CombinePath(relativePath, name);

                if (isCollection)
                {
                    StorageFolder child = await local.CreateFolderAsync(name, CreationCollisionOption.OpenIfExists);
                    await DownloadFolderAsync(itemUri, child, itemPath, counter);
                }
                else
                {
                    Report("Восстановление файлов", itemPath, GetTransferPercent(counter), counter.Completed, counter.Total);
                    using (HttpRequestMessage request = CreateRequest(HttpMethod.Get, itemUri))
                    using (HttpResponseMessage result = await client.SendRequestAsync(request))
                    {
                        if (!result.IsSuccessStatusCode)
                            throw new Exception("WebDAV GET: " + result.StatusCode.ToString() + " — " + name);
                        IBuffer buffer = await result.Content.ReadAsBufferAsync();
                        StorageFile file = await local.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                        await FileIO.WriteBufferAsync(file, buffer);
                    }
                    counter.Completed++;
                    Report("Восстановление файлов", itemPath, GetTransferPercent(counter), counter.Completed, counter.Total);
                }
            }
        }

        private async Task<string> PropFindAsync(Uri uri)
        {
            using (HttpRequestMessage request = CreateRequest(new HttpMethod("PROPFIND"), uri))
            {
                request.Headers.TryAppendWithoutValidation("Depth", "1");
                request.Content = new HttpStringContent("<?xml version=\"1.0\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:resourcetype/><d:getcontentlength/></d:prop></d:propfind>");
                using (HttpResponseMessage response = await client.SendRequestAsync(request))
                {
                    if (!response.IsSuccessStatusCode) throw new Exception("WebDAV PROPFIND: " + response.StatusCode.ToString());
                    return await response.Content.ReadAsStringAsync();
                }
            }
        }

        private async Task EnsureCollectionAsync(Uri uri)
        {
            // Create every path segment so servers that require parent collections work.
            string relative = serverRoot.MakeRelativeUri(uri).ToString();
            string[] segments = relative.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            Uri current = serverRoot;
            foreach (string segment in segments)
            {
                current = new Uri(current.AbsoluteUri.TrimEnd('/') + "/" + segment + "/");
                using (HttpRequestMessage request = CreateRequest(new HttpMethod("MKCOL"), current))
                using (HttpResponseMessage response = await client.SendRequestAsync(request))
                {
                    // 405/409 commonly means the collection already exists or was
                    // created by the parent operation. Other errors are actionable.
                    if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.MethodNotAllowed && response.StatusCode != HttpStatusCode.Conflict)
                        throw new Exception("WebDAV MKCOL: " + response.StatusCode.ToString());
                }
            }
        }

        private HttpRequestMessage CreateRequest(HttpMethod method, Uri uri)
        {
            HttpRequestMessage request = new HttpRequestMessage(method, uri);
            request.Headers.TryAppendWithoutValidation("Authorization", authorization);
            return request;
        }

        private Uri Resolve(string path)
        {
            string relative = (path ?? "").Trim().TrimStart('/');
            return new Uri(serverRoot, relative);
        }

        private static string CombinePath(string first, string second)
        {
            return (first ?? "").Trim('/').Trim() + "/" + (second ?? "").Trim('/').Trim();
        }

        private int GetTransferPercent(ProgressCounter counter)
        {
            if (counter == null || counter.Total <= 0) return 5;
            return 5 + (int)Math.Floor((95.0 * counter.Completed) / counter.Total);
        }

        private void Report(string stage, string detail, int percent, int completed, int total)
        {
            if (progress != null)
                progress.Report(new WebDavProgressInfo(stage, detail, percent, completed, total));
        }

        public void Dispose() { client.Dispose(); }
    }
}
