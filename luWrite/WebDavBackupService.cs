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
    // WebDAV file-level backup. The service never deletes remote or local data;
    // restore merges files into the selected local roots.
    internal sealed class WebDavBackupService : IDisposable
    {
        private readonly HttpClient client = new HttpClient();
        private readonly Uri serverRoot;
        private readonly string authorization;

        public WebDavBackupService(string serverUrl, string user, string password)
        {
            string normalized = (serverUrl ?? "").Trim().TrimEnd('/') + "/";
            serverRoot = new Uri(normalized, UriKind.Absolute);
            authorization = "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes((user ?? "") + ":" + (password ?? "")));
        }

        public async Task<string> CreateBackupAsync(string remoteFolder, IDictionary<string, StorageFolder> roots)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string backupPath = CombinePath(remoteFolder, "backup_" + stamp);
            Uri backupUri = Resolve(backupPath);
            await EnsureCollectionAsync(backupUri);
            foreach (KeyValuePair<string, StorageFolder> root in roots)
            {
                if (root.Value == null) continue;
                Uri categoryUri = Resolve(CombinePath(backupPath, root.Key));
                await EnsureCollectionAsync(categoryUri);
                await UploadFolderAsync(root.Value, categoryUri);
            }
            return backupPath;
        }

        public async Task RestoreBackupAsync(string backupPath, IDictionary<string, StorageFolder> roots)
        {
            Uri backupUri = Resolve(backupPath);
            foreach (KeyValuePair<string, StorageFolder> root in roots)
            {
                if (root.Value == null) continue;
                Uri categoryUri = Resolve(CombinePath(backupPath, root.Key));
                await DownloadFolderAsync(categoryUri, root.Value);
            }
        }

        private async Task UploadFolderAsync(StorageFolder local, Uri remote)
        {
            IReadOnlyList<StorageFolder> folders = await local.GetFoldersAsync();
            foreach (StorageFolder folder in folders)
            {
                Uri child = new Uri(remote.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(folder.Name) + "/");
                await EnsureCollectionAsync(child);
                await UploadFolderAsync(folder, child);
            }
            IReadOnlyList<StorageFile> files = await local.GetFilesAsync();
            foreach (StorageFile file in files)
            {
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
            }
        }

        private async Task DownloadFolderAsync(Uri remote, StorageFolder local)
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
                if (isCollection)
                {
                    StorageFolder child = await local.CreateFolderAsync(name, CreationCollisionOption.OpenIfExists);
                    await DownloadFolderAsync(itemUri, child);
                }
                else
                {
                    using (HttpRequestMessage request = CreateRequest(HttpMethod.Get, itemUri))
                    using (HttpResponseMessage result = await client.SendRequestAsync(request))
                    {
                        if (!result.IsSuccessStatusCode) continue;
                        IBuffer buffer = await result.Content.ReadAsBufferAsync();
                        StorageFile file = await local.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
                        await FileIO.WriteBufferAsync(file, buffer);
                    }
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

        public void Dispose() { client.Dispose(); }
    }
}
