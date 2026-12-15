using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Yumant
{
    public static class WordStatisticsJournal
    {
        private const string JournalFileName =
            "Yumant_WordStatistics.log";

        private const string BaselineFileName =
            "Yumant_WordStatisticsBaseline.dat";

        private static readonly SemaphoreSlim OperationSemaphore =
            new SemaphoreSlim(1, 1);

        private static async Task<StorageFile> GetJournalFileAsync()
        {
            return await ApplicationData.Current.LocalFolder
                .CreateFileAsync(
                    JournalFileName,
                    CreationCollisionOption.OpenIfExists
                );
        }

        private static async Task<StorageFile> GetBaselineFileAsync()
        {
            return await ApplicationData.Current.LocalFolder
                .CreateFileAsync(
                    BaselineFileName,
                    CreationCollisionOption.OpenIfExists
                );
        }

        public static int CountWords(string text)
        {
            if (String.IsNullOrEmpty(text))
                return 0;

            // Avoid Trim + Regex.Split: both allocate extra strings/arrays for
            // large diary and project documents. Keep the same whitespace rule
            // as the editor's incremental word counter.
            int count = 0;
            bool inWord = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (Char.IsWhiteSpace(text[i]))
                {
                    inWord = false;
                }
                else if (!inWord)
                {
                    inWord = true;
                    count++;
                }
            }
            return count;
        }

        private static string EncodePath(string path)
        {
            return Convert.ToBase64String(
                Encoding.UTF8.GetBytes(path)
            );
        }

        private static string DecodePath(string value)
        {
            byte[] bytes = Convert.FromBase64String(value);

            return Encoding.UTF8.GetString(bytes, 0, bytes.Length);
        }

        private static async Task<Dictionary<string, int>>
            ReadBaselinesAsync()
        {
            Dictionary<string, int> result =
                new Dictionary<string, int>(
                    StringComparer.OrdinalIgnoreCase
                );

            try
            {
                StorageFile file = await GetBaselineFileAsync();

                string content = await FileIO.ReadTextAsync(file);

                string[] lines = content.Split(
                    new char[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries
                );

                foreach (string line in lines)
                {
                    string[] parts = line.Split('|');

                    if (parts.Length != 2)
                        continue;

                    try
                    {
                        string path = DecodePath(parts[0]);
                        int words;

                        if (Int32.TryParse(parts[1], out words))
                            result[path] = words;
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            return result;
        }

        private static async Task SaveBaselinesAsync(
            Dictionary<string, int> baselines)
        {
            StringBuilder builder = new StringBuilder();

            foreach (KeyValuePair<string, int> item in baselines)
            {
                builder.Append(EncodePath(item.Key));
                builder.Append("|");
                builder.Append(item.Value);
                builder.AppendLine();
            }

            StorageFile file = await GetBaselineFileAsync();

            await FileIO.WriteTextAsync(file, builder.ToString());
        }

        public static async Task InitializeBaselineAsync(
            StorageFile file,
            string source,
            int currentWordCount)
        {
            if (file == null)
                return;

            if (String.IsNullOrEmpty(file.Path))
                return;

            if (source != "Diary" && source != "Projects")
                return;

            await OperationSemaphore.WaitAsync();

            try
            {
                Dictionary<string, int> baselines =
                    await ReadBaselinesAsync();

                if (!baselines.ContainsKey(file.Path))
                {
                    baselines[file.Path] = currentWordCount;

                    await SaveBaselinesAsync(baselines);
                }
            }
            catch
            {
            }
            finally
            {
                OperationSemaphore.Release();
            }
        }

        public static async Task RecordSavedWithDateAsync(
            StorageFile file,
            string source,
            int newWordCount,
            DateTime recordDate,
            string filePath = null,
            string projectName = null)
        {
            if (file == null)
                return;

            if (String.IsNullOrEmpty(file.Path))
                return;

            if (source != "Diary" && source != "Projects")
                return;

            await OperationSemaphore.WaitAsync();

            try
            {
                Dictionary<string, int> baselines =
                    await ReadBaselinesAsync();

                int oldWordCount;

                if (!baselines.TryGetValue(
                    file.Path,
                    out oldWordCount))
                {
                    baselines[file.Path] = newWordCount;

                    await SaveBaselinesAsync(baselines);
                    return;
                }

                int addedWords = newWordCount - oldWordCount;

                if (addedWords < 0)
                    addedWords = 0;

                baselines[file.Path] = newWordCount;

                await SaveBaselinesAsync(baselines);

                if (addedWords == 0)
                    return;

                StorageFile journal =
                    await GetJournalFileAsync();

                string record =
                    recordDate.Ticks.ToString() +
                    "|" + source +
                    "|" + addedWords.ToString();

                if (!String.IsNullOrEmpty(filePath))
                {
                    record += "|" + EncodePath(filePath) +
                        "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes(projectName ?? String.Empty));
                }
                record += Environment.NewLine;

                await FileIO.AppendTextAsync(journal, record);
            }
            catch
            {
            }
            finally
            {
                OperationSemaphore.Release();
            }
        }
    }
}